using System.Buffers.Binary;
using System.Numerics;
using BymlLibrary;
using HKCLTool;
using Revrs;
using ZstdSharp;

namespace PhysicsTool.Core;

// Edits are source-local. World poses, model vertices and collision are derived from
// the original scene each time, avoiding cumulative drift through undo or repeated moves.
internal sealed partial class ShrinePlacementEditor
{
    private readonly ShrineSceneAssets _original;
    private readonly ShrineFieldCollision _field;
    private readonly Dictionary<int,int> _pairedKeys = new();
    private readonly HashSet<int> _farKeys = [];
    private readonly HashSet<ulong> _ambiguousIds;
    private Dictionary<string,BphscDocument> _changedTiles = new();
    private bool _fieldHistory;
    internal bool HasFieldChanges => _changedTiles.Count != 0;
    internal bool HasFieldEntry(ShrineActor actor) => _field.HasEntry(actor);
    private readonly string _root;
    private readonly HashSet<string> _savedOverrides = [];
    private readonly Dictionary<string, byte[]> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<int> _mergePartsOwners = [];
    private readonly Dictionary<int, string?> _placementOnlyRestrictions = new();
    private sealed record Copy(int Original, ulong Hash, ulong PlacementId, uint SrtHash);
    private sealed record Addition(ShrineActor Actor, uint SrtHash, VisualModelData Model);
    private sealed record State(Dictionary<int, ShrineTransform> Transforms, HashSet<int> Deleted, Dictionary<int, Copy> Copies,
        Dictionary<int, GroundControlEdit> Groups)
    {
        internal Dictionary<int, Addition> Additions { get; init; } = new();
        internal Dictionary<int, ChestSettings> Chests { get; init; } = new();
    }
    private State _state = new(new(), new(), new(), new());
    private readonly Stack<State> _undo = new(), _redo = new();
    private int[] _keys;
    private int _nextKey;
    internal ShrineSceneDocument Scene { get; private set; }
    internal VisualModelData Model { get; private set; }
    internal BphscDocument? Compound { get; private set; }
    internal bool Dirty { get; private set; }
    internal bool CanUndo => _undo.Count != 0;
    internal bool CanRedo => _redo.Count != 0;
    internal bool PlacementOnly { get; private set; }
    // Actor-owned edits have no compound history to discard when opting into placement-only mode.
    internal bool UpdatesCompound => !PlacementOnly && _original.Compound is { Water.Count: 0, ExternalMeshCount: 0 };
    internal bool CanChangeEditMode => (!PlacementOnly && !UpdatesCompound && !_fieldHistory) || (!Dirty && !CanUndo && !CanRedo);
    internal void SetPlacementOnly(bool value)
    {
        if (value == PlacementOnly) return;
        if (!CanChangeEditMode) throw new InvalidOperationException("Reopen the scene before changing its editing mode. Save your changes first.");
        PlacementOnly = value;
        _populationRestrictions.Clear();
    }
    internal int SourceCount => _sources.Count;
    internal string ResourceRoot => _root;
    internal VisualModelData PreviewMove(int index, Vector3 worldDelta)
        => PreviewMove([index], worldDelta);

    internal VisualModelData PreviewMove(IEnumerable<int> indices, Vector3 worldDelta)
        => PreviewTransform(indices, Matrix4x4.CreateTranslation(worldDelta));

    internal VisualModelData PreviewTransform(IEnumerable<int> indices, Matrix4x4 worldDelta)
    {
        var owners = indices.ToHashSet();
        if (!PlacementOnly && _pairedKeys.Count != 0)
            foreach (int index in owners.ToArray())
                if (_pairedKeys.TryGetValue(_keys[index],out int partner)) owners.Add(Array.IndexOf(_keys,partner));
        foreach (var actor in Scene.Actors) if (owners.Contains(actor.ParentIndex)) owners.Add(actor.Index);
        var model = new VisualModelData { SourcePath = Model.SourcePath, BoundsMinimum = Model.BoundsMinimum, BoundsMaximum = Model.BoundsMaximum };
        foreach (var mesh in Model.Meshes)
        {
            if (ShrineSceneAssets.MeshActorIndex(mesh) is { } owner && owners.Contains(owner)) ShrineSceneAssets.AddMesh(model, mesh, worldDelta, mesh.Name);
            else { model.Meshes.Add(mesh); model.TriangleCount += mesh.Indices.Length / 3; }
        }
        return model;
    }

    internal ShrinePlacementEditor(ShrineSceneAssets assets, string root, CancellationToken token = default)
    {
        _original = assets; _root = Path.GetFullPath(root); Scene = assets.Scene; Model = assets.Model; Compound = assets.Compound;
        _keys = assets.Scene.Actors.Select(a => a.Index).ToArray(); _nextKey = _keys.Length;
        foreach (var actor in assets.Scene.Actors.Where(a => a.IsMergeParts))
            for (int owner = actor.Index; owner >= 0 && _mergePartsOwners.Add(owner); owner = assets.Scene.Actors[owner].ParentIndex) { }
        foreach (string path in assets.Scene.Actors.Select(a => a.SourceScene).Distinct(StringComparer.OrdinalIgnoreCase))
            _sources[path] = BphscDocument.ReadResource(assets.Overlay?.Resolve(path) ?? path, [root]);
        // Keep empty companion files too: the scene is always exported as a pair.
        string source = Path.GetFullPath(assets.Model.SourcePath);
        bool HasSource(string path) => _sources.Keys.Any(p => Path.GetFullPath(p).Equals(Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase));
        if (!HasSource(source)) _sources[source] = BphscDocument.ReadResource(assets.Overlay?.Resolve(source) ?? source, [root]);
        if (ShrineSceneCatalog.Companion(source,assets.Overlay) is { } other && !HasSource(other)) _sources[other] = BphscDocument.ReadResource(assets.Overlay?.Resolve(other) ?? other, [root]);
        _field = ShrineFieldCollision.Load(assets,_root,_sources.Keys,token);
        var shared = Scene.Actors.GroupBy(CollisionId).Where(g=>g.Count()>1).ToDictionary(g=>g.Key,g=>g.Count());
        if (_field.Sources.Count > 0)
        foreach (var (farKey,nearKey) in ShrineSceneAssets.FarModelOwners(Scene))
        {
            var far = Scene.Actors[farKey];
            var near = Scene.Actors[nearKey];
            if (CollisionId(near) != CollisionId(far) || shared.GetValueOrDefault(CollisionId(near)) != 2 ||
                !HasFieldEntry(near) || near.ParentIndex != far.ParentIndex || ShrineTransform.Local(near) != ShrineTransform.Local(far)) continue;
            _pairedKeys.Add(nearKey,farKey);
            _pairedKeys.Add(farKey,nearKey);
            _farKeys.Add(farKey);
            shared.Remove(CollisionId(near));
        }
        _ambiguousIds = shared.Keys.ToHashSet();
    }

    internal string? EditRestriction(int index)
    {
        var reason = SingleRestriction(index);
        if (reason != null || PlacementOnly || !_pairedKeys.TryGetValue(_keys[index],out int partner)) return reason;
        int sibling = Array.IndexOf(_keys,partner);
        return sibling < 0 ? "Linked model is missing." : SingleRestriction(sibling);
    }

    private string? SingleRestriction(int index)
    {
        if (_state.Additions.ContainsKey(_keys[index])) return null;
        var actor = Scene.Actors[index];
        if (_mergePartsOwners.Contains(_keys[index]))
            return "MergeParts are hidden and protected from editing, including changes through their parent scene.";
        if (actor.Name.StartsWith("GroundControlActor", StringComparison.Ordinal))
            return "Use the GroundControl inspector to move this controller and its collision group together.";
        if (_original.Scene.Actors.Count(a => a.SourceScene == actor.SourceScene && a.SourceIndex == actor.SourceIndex) != 1)
            return "This merged BANC is reused by several placements. Move its parent scene instead of changing every copy.";
        bool fieldActor = !PlacementOnly && !UpdatesCompound &&
            (_original.CompoundPath == null || _original.Compound != null) && actor.MergedPath.Length == 0 &&
            _field.CanMove(actor, _original.ActiveRigidBodies.Contains(actor.Name), _original.NonPhysicalActors.Contains(actor.Name)) &&
            !Scene.Actors.Any(a => a.ParentIndex == index);
        if (fieldActor && _ambiguousIds.Contains(CollisionId(actor))) return "Collision ownership is ambiguous for this placement.";
        if (PlacementOnly || fieldActor)
        {
            var branch = new HashSet<int> { index };
            foreach (var item in Scene.Actors)
            {
                if (branch.Contains(item.ParentIndex)) branch.Add(item.Index);
                if (!branch.Contains(item.Index)) continue;
                int key = _state.Copies.GetValueOrDefault(_keys[item.Index])?.Original ?? _keys[item.Index];
                if (_state.Additions.ContainsKey(key)) continue;
                if (!_placementOnlyRestrictions.TryGetValue(key, out var restriction))
                {
                    var original = _original.Scene.Actors[key];
                    if (original.Name.StartsWith("GroundControlActor", StringComparison.Ordinal) || original.GroupId != 0 || original.GroupGuid != 0)
                        restriction = "This placement belongs to a moving physics group. Edit it with its matching collision instead.";
                    else
                    {
                        var record = OriginalRecord(original);
                        if (record.ContainsKey("Rails") || (record.TryGetValue("Phive", out var phive) && phive.GetMap().Any(p => p.Key != "Placement")))
                            restriction = "This placement has rails or physics constraints that need coordinated editing.";
                    }
                    _placementOnlyRestrictions[key] = restriction;
                }
                if (restriction != null) return restriction;
            }
            return null;
        }
        if (_original.Compound == null) return "No matching BPHSC is loaded. Enable Placement only to edit BANC actors without rebuilding collision.";
        if (_original.Compound.Water.Count != 0 || _original.Compound.ExternalMeshCount != 0)
            return "This map has water or external collision meshes. Enable Placement only to edit BANC actors without rebuilding collision.";
        return null;
    }

    internal void Move(int index, Vector3 localPosition)
        => SetTransform(index, ShrineTransform.Local(Scene.Actors[index]) with { Position = localPosition });

    internal void SetTransform(int index, ShrineTransform transform)
    {
        if (EditRestriction(index) is { } reason) throw new NotSupportedException(reason);
        transform.Validate();
        if (transform == ShrineTransform.Local(Scene.Actors[index])) return;
        var next = new Dictionary<int,ShrineTransform>(_state.Transforms);
        SetLocal(next,_keys[index],transform);
        Commit(_state with { Transforms = next });
    }

    private void SetLocal(Dictionary<int,ShrineTransform> transforms, int key, ShrineTransform value)
    {
        transforms[key] = value;
        if (!PlacementOnly && _pairedKeys.TryGetValue(key,out int partner)) transforms[partner] = value;
    }

    internal void MoveTogether(IEnumerable<int> indices, Vector3 worldDelta)
        => TransformTogether(indices, Matrix4x4.CreateTranslation(worldDelta));

    internal void TransformTogether(IEnumerable<int> indices, Matrix4x4 worldDelta)
    {
        ShrineTransform.Decompose(worldDelta, out _, out _, out _);
        var selected = indices.ToHashSet();
        if (selected.Count == 0 || worldDelta == Matrix4x4.Identity) return;
        var next = new Dictionary<int, ShrineTransform>(_state.Transforms);
        foreach (int index in selected)
        {
            var actor = Scene.Actors[index];
            // A selected descendant already inherits the selected ancestor's move.
            int ancestor = actor.ParentIndex;
            while (ancestor >= 0 && !selected.Contains(ancestor)) ancestor = Scene.Actors[ancestor].ParentIndex;
            if (ancestor >= 0) continue;
            if (EditRestriction(index) is { } reason) throw new NotSupportedException(reason);
            var parent = actor.ParentIndex < 0 ? Matrix4x4.Identity : Scene.Actors[actor.ParentIndex].WorldTransform;
            if (!Matrix4x4.Invert(parent, out var inverse)) throw new InvalidOperationException("Parent placement cannot be inverted.");
            SetLocal(next,_keys[index], ShrineTransform.SameLinear(worldDelta, Matrix4x4.Identity)
                ? ShrineTransform.Local(actor) with { Position = actor.LocalPosition + Vector3.TransformNormal(worldDelta.Translation, inverse) }
                : ShrineTransform.FromMatrix(actor.WorldTransform * worldDelta * inverse));
        }
        Commit(_state with { Transforms = next });
    }

    internal void SetChest(int index, ChestSettings settings)
    {
        var actor = Scene.Actors[index];
        if (actor.Chest == null) throw new InvalidOperationException("Not a chest.");
        if (settings == actor.Chest) return;
        int key = _keys[index];
        if (!_state.Additions.ContainsKey(key) && !_state.Copies.ContainsKey(key) &&
            _original.Scene.Actors.Count(a => a.SourceScene == actor.SourceScene && a.SourceIndex == actor.SourceIndex) != 1)
            throw new InvalidOperationException("This chest is shared by several instances of a merged placement.");
        if (settings.Drop != actor.Chest.Drop && settings.Drop.Length != 0)
        {
            if (settings.Drop.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
                throw new ArgumentException("Enter an actor name without a path or extension.");
            var pack = Path.Combine(_root, "Pack", "Actor", settings.Drop + ".pack.zs");
            if (!File.Exists(_original.Overlay?.Resolve(pack) ?? pack))
                throw new ArgumentException("Chest contents must be an installed actor.");
        }
        Commit(_state with { Chests = new(_state.Chests) { [key] = settings } });
    }

    private static void WriteChest(Byml record, ShrineActor actor, ChestSettings? original)
    {
        if (actor.Chest is not { } chest || chest == original) return;
        var map = record.GetMap();
        if (!map.TryGetValue("Dynamic", out var node))
            map["Dynamic"] = node = new Byml(new Dictionary<string, Byml>());
        var data = node.GetMap();
        void Set(string field, string value, string? previous)
        {
            if (value == previous) return;
            if (value.Length == 0) data.Remove(field);
            else data[field] = new Byml(value);
        }
        Set("Drop__DropActor", chest.Drop, original?.Drop);
        Set("MimicTexture", chest.Mimic, original?.Mimic);
    }

    private void Commit(State next)
    {
        Rebuild(next);
        _undo.Push(_state); _redo.Clear(); _state = next; Dirty = true;
    }
    internal void Undo() { if (_undo.TryPeek(out var next)) { Rebuild(next); _undo.Pop(); _redo.Push(_state); _state = next; Dirty = true; } }
    internal void Redo() { if (_redo.TryPeek(out var next)) { Rebuild(next); _redo.Pop(); _undo.Push(_state); _state = next; Dirty = true; } }

    private void Rebuild(State state)
    {
        var actors = new List<ShrineActor>(); var moves = new Dictionary<ulong, Matrix4x4>();
        var groupMoves = new Dictionary<ulong, Matrix4x4>();
        var memberMoves = new Dictionary<ulong, Matrix4x4>();
        var deltas = new Dictionary<int, Matrix4x4>();
        var keys = _original.Scene.Actors.Select(a => a.Index).Where(i => !state.Deleted.Contains(i)).Concat(state.Copies.Keys.Order()).Concat(state.Additions.Keys.Order()).ToArray();
        var indices = keys.Select((key, index) => (key, index)).ToDictionary(p => p.key, p => p.index);
        foreach (int key in keys)
        {
            var copy = state.Copies.GetValueOrDefault(key);
            var addition = state.Additions.GetValueOrDefault(key);
            var original = addition?.Actor ?? _original.Scene.Actors[copy?.Original ?? key];
            var local = state.Transforms.GetValueOrDefault(key, ShrineTransform.Local(original));
            int parentIndex = original.ParentIndex < 0 ? -1 : indices[original.ParentIndex];
            var parent = parentIndex < 0 ? Matrix4x4.Identity : actors[parentIndex].WorldTransform;
            var transform = ShrineSceneAssets.Placement(original with { Position = local.Position, Rotation = local.Rotation, Scale = local.Scale }) * parent;
            var actor = original with { Index = actors.Count, ParentIndex = parentIndex, Hash = copy?.Hash ?? original.Hash,
                PlacementId = copy?.PlacementId ?? original.PlacementId, LocalPosition = local.Position, Rotation = local.Rotation,
                Scale = local.Scale, Position = transform.Translation, WorldTransform = transform };
            actor = ApplyGroupIdentity(actor, original, state);
            if (state.Chests.TryGetValue(key, out var chest)) actor = actor with { Chest = chest };
            actors.Add(actor);
            if (transform == original.WorldTransform) { if (copy != null) deltas.Add(actor.Index, Matrix4x4.Identity); continue; }
            if (!Matrix4x4.Invert(original.WorldTransform, out var inverse)) throw new NotSupportedException("The original actor transform cannot be inverted.");
            var delta = ShrineTransform.SameLinear(transform, original.WorldTransform)
                ? Matrix4x4.CreateTranslation(transform.Translation - original.Position) : inverse * transform;
            if (original.Name.StartsWith("GroundControlActor", StringComparison.Ordinal) && !state.Groups.ContainsKey(key))
                throw new NotSupportedException("Moving a parent containing a GroundControl requires coordinated group edits.");
            deltas.Add(actor.Index, delta);
            ulong id = actor.PlacementId != 0 ? actor.PlacementId : actor.Hash;
            if (!PlacementOnly && addition == null && !_farKeys.Contains(key))
            {
                if (!UpdatesCompound && original.GroupGuid != 0)
                {
                    memberMoves.Add(id,delta);
                    continue;
                }
                if (_ambiguousIds.Contains(id)) throw new NotSupportedException("A moved actor shares its placement ID with another scene instance. Collision ownership is ambiguous.");
                if (!moves.TryAdd(id, delta)) throw new InvalidDataException("Moved actors share a collision placement identifier.");
            }
        }
        ulong CollisionId(ShrineActor a) => a.PlacementId != 0 ? a.PlacementId : a.Hash;
        var compound = !UpdatesCompound ? _original.Compound : _original.Compound?.EditActors(state.Deleted.Select(i => CollisionId(_original.Scene.Actors[i])).ToHashSet(),
            state.Copies.Values.Select(c => new BphscActorCopy(CollisionId(_original.Scene.Actors[c.Original]), c.PlacementId != 0 ? c.PlacementId : c.Hash, c.SrtHash)).ToArray()).TransformActors(moves);
        if (UpdatesCompound) compound = RebuildGroundControls(compound, actors, indices, state);
        if (!UpdatesCompound && memberMoves.Count > 0)
        {
            foreach (int key in state.Groups.Keys)
            {
                var controller = _original.Scene.Actors[key];
                if (_field.GroupOwner(controller) == null) throw new NotSupportedException("Incomplete field collision group.");
                groupMoves.Add(controller.GroupGuid,memberMoves.GetValueOrDefault(CollisionId(controller),Matrix4x4.Identity));
            }
        }
        var changedTiles = _field.Rebuild(moves,groupMoves,memberMoves);
        if (_original.CompoundPath is {} single && changedTiles.TryGetValue(single,out var updated)) compound = updated;
        var model = new VisualModelData { SourcePath = _original.Model.SourcePath, BoundsMinimum = _original.Model.BoundsMinimum,
            BoundsMaximum = _original.Model.BoundsMaximum, TriangleCount = 0 };
        // Preserve draw order and GPU buffer identity for ordinary moves, including undo.
        if (state.Deleted.Count == 0 && state.Copies.Count == 0 && state.Additions.Count == 0)
        {
            foreach (var mesh in _original.Model.Meshes)
            {
                if (ShrineSceneAssets.MeshActorIndex(mesh) is int owner && deltas.TryGetValue(owner, out var delta))
                    ShrineSceneAssets.AddMesh(model, mesh, delta, mesh.Name);
                else { model.Meshes.Add(mesh); model.TriangleCount += mesh.Indices.Length / 3; }
            }
        }
        else RebuildPopulation();
        void RebuildPopulation()
        {
            var meshes = _original.Model.Meshes.ToLookup(ShrineSceneAssets.MeshActorIndex);
            // Terrain belongs to the scene, not to any placement or collision actor.
            foreach (var mesh in meshes[null])
            {
                model.Meshes.Add(mesh);
                model.TriangleCount += mesh.Indices.Length / 3;
            }
            foreach (var actor in actors)
            {
                int key = keys[actor.Index], originalIndex = state.Copies.GetValueOrDefault(key)?.Original ?? key;
                if (state.Additions.TryGetValue(key, out var addition))
                {
                    if (addition.Model.Meshes.Count == 0) BotwMapMarker.Add(model, actor.Index, actor.Name, actor.WorldTransform);
                    foreach (var mesh in addition.Model.Meshes)
                        ShrineSceneAssets.AddMesh(model, mesh, actor.WorldTransform, actor.Index + ":" + actor.Name + "/" + mesh.Name);
                    continue;
                }
                foreach (var mesh in meshes[originalIndex])
                {
                    string name = actor.Index + mesh.Name[mesh.Name.IndexOf(':')..];
                    if (deltas.TryGetValue(actor.Index, out var delta) || actor.Index != originalIndex)
                        ShrineSceneAssets.AddMesh(model, mesh, deltas.GetValueOrDefault(actor.Index, Matrix4x4.Identity), name);
                    else { model.Meshes.Add(mesh); model.TriangleCount += mesh.Indices.Length / 3; }
                }
            }
        }
        _changedTiles = changedTiles;
        _fieldHistory |= HasFieldChanges;
        Scene = new(actors); Model = model; Compound = compound; _keys = keys;
    }

    internal string Save(string destination, bool toOverlay = false)
    {
        var overlay = toOverlay ? _original.Overlay ?? throw new InvalidOperationException("No mod overlay selected.") : null;
        destination = Path.GetFullPath(destination);
        var relative = Path.GetRelativePath(_root, destination);
        if (relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) && !Path.IsPathRooted(relative))
            throw new InvalidOperationException("Choose an output folder outside the game dump.");
        var output = new Dictionary<string, byte[]>();
        foreach (var (path, bytes) in _sources)
        {
            var changed = Scene.Actors.Where(a => a.SourceScene == path && (_state.Additions.ContainsKey(_keys[a.Index]) || _state.Copies.ContainsKey(_keys[a.Index]) ||
                ShrineTransform.Local(a) != ShrineTransform.Local(_original.Scene.Actors[_keys[a.Index]]) ||
                a.GroupId != _original.Scene.Actors[_keys[a.Index]].GroupId || a.GroupGuid != _original.Scene.Actors[_keys[a.Index]].GroupGuid ||
                _state.Groups.ContainsKey(_keys[a.Index]) || a.Chest != _original.Scene.Actors[_keys[a.Index]].Chest)).ToArray();
            var deleted = _state.Deleted.Select(i => _original.Scene.Actors[i]).Where(a => a.SourceScene == path).Select(a => a.SourceIndex).ToHashSet();
            byte[] saved = bytes;
            if (changed.Length > 0 || deleted.Count > 0)
            {
                var byml = Byml.FromBinary(bytes);
                if (!byml.GetMap().ContainsKey("Actors")) byml.GetMap()["Actors"] = new Byml(new List<Byml>());
                var array = byml.GetMap()["Actors"].GetArray();
                // Clone copies from the untouched source before editing the original.
                foreach (var actor in changed.OrderByDescending(a => _state.Copies.ContainsKey(_keys[a.Index])))
                {
                    if (_state.Additions.TryGetValue(_keys[actor.Index], out var addition))
                    {
                        var added = AddedRecord(actor, addition.SrtHash);
                        WriteChest(added, actor, addition.Actor.Chest);
                        array.Add(added);
                        continue;
                    }
                    var copy = _state.Copies.GetValueOrDefault(_keys[actor.Index]);
                    var original = _original.Scene.Actors[copy?.Original ?? _keys[actor.Index]];
                    var record = copy == null ? array[actor.SourceIndex] : Byml.FromBinary(array[actor.SourceIndex].ToBinary(Endianness.Little, 7));
                    if (copy != null)
                    {
                        record.GetMap()["Hash"] = new Byml(copy.Hash); record.GetMap()["SRTHash"] = new Byml(copy.SrtHash);
                        if (copy.PlacementId != 0) record.GetMap()["Phive"].GetMap()["Placement"].GetMap()["ID"] = new Byml(copy.PlacementId);
                        array.Add(record);
                    }
                    void Write(string name, Vector3 value, Vector3 previous)
                    {
                        if (copy != null || value != previous) record.GetMap()[name] = new Byml(new List<Byml> { new(value.X), new(value.Y), new(value.Z) });
                    }
                    Write("Translate", actor.LocalPosition, original.LocalPosition);
                    Write("Rotate", actor.Rotation, original.Rotation);
                    Write("Scale", actor.Scale, original.Scale);
                    WriteGroundControl(record, actor, original);
                    WriteChest(record, actor, original.Chest);
                }
                foreach (int index in deleted.OrderDescending()) array.RemoveAt(index);
                bool little = bytes[0] == (byte)'Y';
                ushort version = little ? BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2)) : BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2));
                saved = byml.ToBinary(little ? Endianness.Little : Endianness.Big, version);
                var check = ShrineSceneDocument.Parse(saved);
                foreach (var actor in changed)
                {
                    var savedActor = check.Actors.Single(a => a.Hash == actor.Hash);
                    if (savedActor.Chest != actor.Chest) throw new InvalidDataException("BANC chest verification failed.");
                    if (savedActor.Position != actor.LocalPosition || savedActor.Rotation != actor.Rotation || savedActor.Scale != actor.Scale)
                        throw new InvalidDataException("BANC transform verification failed.");
                    if (savedActor.GroupId != actor.GroupId || savedActor.GroupGuid != actor.GroupGuid)
                        throw new InvalidDataException("BANC GroundControl verification failed.");
                }
            }
            if (overlay == null || changed.Length != 0 || deleted.Count != 0 || _savedOverrides.Contains(path))
                Put(path,saved);
        }
        if (UpdatesCompound && Compound != null && _original.CompoundPath is { } compoundPath)
        {
            var bytes = Compound.Snapshot(); _ = BphscDocument.Parse(bytes);
            if (overlay == null || _savedOverrides.Contains(compoundPath) || !_original.Compound!.Snapshot().AsSpan().SequenceEqual(bytes))
                Put(compoundPath,bytes);
        }
        foreach (var (file, original) in _field.Sources)
        {
            if (!_changedTiles.TryGetValue(file, out var tile) && !_savedOverrides.Contains(file)) continue;
            byte[] bytes = (tile ?? original).Snapshot();
            _ = BphscDocument.ParseField(bytes);
            Put(file,bytes);
        }
        if(overlay!=null)
        {
            foreach(var (logical,bytes) in output)
            {
                var existing=overlay.Resolve(logical);
                var target=existing!=logical ? existing : overlay.Target(logical);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                AtomicFile.WriteAllBytes(target,bytes);
                _savedOverrides.Add(logical);
            }
            Dirty=false; return overlay.Root;
        }
        void Put(string logical,byte[] bytes)
        {
            string actual=overlay?.Resolve(logical) ?? logical;
            output.Add(overlay==null ? Relative(logical) : logical,Encode(actual,bytes));
        }
        string name = Path.GetFileName(_original.Model.SourcePath).Split('_')[0].Split('.')[0];
        string folder = Path.Combine(destination, name + "-Edited-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        string staging = folder + ".partial";
        Directory.CreateDirectory(staging);
        foreach (var (path, bytes) in output)
        {
            string target = Path.Combine(staging, "romfs", path); Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            AtomicFile.WriteAllBytes(target, bytes);
            if (!File.ReadAllBytes(target).AsSpan().SequenceEqual(bytes)) throw new IOException("Shrine output verification failed.");
        }
        Directory.Move(staging, folder); Dirty = false; return folder;
    }

    private string Relative(string path)
    {
        string relative = Path.GetRelativePath(_root, path);
        if (relative.StartsWith("..") || Path.IsPathRooted(relative)) throw new InvalidOperationException("Scene resource is outside the selected romfs.");
        return relative;
    }
    private static byte[] Encode(string path, byte[] bytes)
    {
        if (!path.EndsWith(".zs", StringComparison.OrdinalIgnoreCase)) return bytes;
        using var compressor = new Compressor(9); return compressor.Wrap(bytes).ToArray();
    }
}
