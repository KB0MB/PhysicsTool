using System.Numerics;

namespace PhysicsTool.Core;

// Field actors are linked by placement ID, not necessarily by the tile under
// their origin. Keep the original documents immutable across moves and undo.
internal sealed class ShrineFieldCollision
{
    private readonly Dictionary<string,BphscDocument> _sources = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<ulong,(string Path, BphscActorLink Link)> _owners = new();
    private readonly HashSet<ulong> _protected = new();
    private readonly Dictionary<ulong,string> _water = new();
    private bool _incomplete;
    internal IReadOnlyDictionary<string,BphscDocument> Sources => _sources;

    internal static IEnumerable<string> Tiles(string relative)
    {
        string? field = Path.GetDirectoryName(relative);
        string cell = ShrineSceneCatalog.SceneName(Path.GetFileName(relative));
        if (field is not ("MainField" or "MinusField") || cell.Length != 3 ||
            cell[0] is < 'A' or > 'J' || cell[1] != '-' || cell[2] is < '1' or > '8') yield break;
        for (int x = 0; x < 4; x++)
            for (int z = 0; z < 4; z++)
                yield return Path.Combine("Phive","StaticCompoundBody",field,$"{field}_{cell}_X{x}_Z{z}.Nin_NX_NVN.bphsc");
    }

    internal static ShrineFieldCollision Load(ShrineSceneAssets assets, string root, IEnumerable<string> scenes, CancellationToken token)
    {
        var result = new ShrineFieldCollision();
        if (assets.CompoundPath is {} single)
        {
            if (assets.Compound is {} doc && (doc.Water.Count != 0 || doc.ExternalMeshCount != 0))
                result.Add(single,doc);
            return result;
        }
        string relative = Path.GetRelativePath(Path.Combine(root,"Banc"),assets.Model.SourcePath);
        string Read(string path) => assets.Overlay?.Resolve(path) ?? path;
        foreach (string tile in Tiles(relative))
        {
            token.ThrowIfCancellationRequested();
            string file = Path.Combine(root,tile);
            if (File.Exists(Read(file+".zs"))) file += ".zs";
            if (File.Exists(Read(file))) result.ReadFile(file,Read(file),root);
            else result._incomplete = true;
        }
        foreach (var scene in scenes)
        {
            token.ThrowIfCancellationRequested();
            if (Path.GetFileName(Path.GetDirectoryName(scene)) != "Cave") continue;
            if (ShrineSceneCatalog.FindCompound(root,scene,assets.Overlay) is {} file && !result._sources.ContainsKey(file))
                result.ReadFile(file,Read(file),root);
        }
        return result;
    }

    private void ReadFile(string path, string actual, string root)
    {
        try { Add(path,BphscDocument.ParseField(BphscDocument.ReadResource(actual,[root]))); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException or OverflowException)
        {
            // Unreadable tiles must not turn into editable, unlinked placements.
            _incomplete = true;
            System.Diagnostics.Trace.TraceWarning($"Skipped collision {actual}: {ex.Message}");
        }
    }

    private void Add(string path, BphscDocument doc)
    {
        _sources.Add(path,doc);
        foreach (var volume in doc.Water)
        {
            ulong id = doc.WaterOwner(volume), other = doc.OtherWaterId(volume);
            if (other != 0) _protected.Add(other);
            if (id == 0) continue;
            if (volume.BodyIndex != 0 || (!_water.TryAdd(id,path) && _water[id] != path)) _protected.Add(id);
        }
        foreach (var link in doc.ActorLinks)
        {
            if (!_owners.TryAdd(link.Hash,(path,link)) || link.GroupId != 0 || link.BodyIndex != 0 ||
                (link.FirstInstance == uint.MaxValue) != (link.EndInstance == uint.MaxValue))
                _protected.Add(link.Hash);
        }
    }

    private bool Known(ulong id) => _owners.ContainsKey(id) || _water.ContainsKey(id);
    internal bool HasEntry(ShrineActor actor) => Known(actor.Hash) || Known(actor.PlacementId);
    internal bool CanMove(ShrineActor actor, bool active, bool nonPhysical)
    {
        ulong id = actor.PlacementId != 0 ? actor.PlacementId : actor.Hash;
        if (_protected.Contains(id) || _protected.Contains(actor.Hash) || id != actor.Hash && Known(actor.Hash)) return false;
        if (_water.ContainsKey(id)) return true;
        if (!_owners.ContainsKey(id)) return active || (nonPhysical && !_incomplete && _sources.Count > 0);
        // Water volumes and terrain are separate from the actor's compound instances.
        return !actor.Name.Contains("Water",StringComparison.OrdinalIgnoreCase) || active;
    }

    // A field repeats the body frame in sibling tiles, but only the owning
    // tile has the member links. Never relocate a partial or split assembly.
    internal BphscDocument? GroupOwner(ShrineActor controller)
    {
        if (_incomplete || controller.GroupGuid == 0 || controller.GroupId == 0) return null;
        BphscDocument? owner = null;
        BphscBody? frame = null;
        foreach (var doc in _sources.Values)
        {
            var bodies = doc.Bodies.Where(b=>b.PlacementGroupId==controller.GroupGuid).ToArray();
            if (bodies.Length == 0) continue;
            var body = bodies[0];
            if (bodies.Length != 1 || body.Index == 0 || doc.Water.Any(w=>w.BodyIndex==body.Index) ||
                frame != null && (body.Position != frame.Position || body.Rotation != frame.Rotation)) return null;
            frame = body;
            if (body.GroupId == 0 && !doc.ActorLinks.Any(l=>l.BodyIndex==body.Index)) continue;
            if (owner != null || body.GroupId != controller.GroupId ||
                doc.ActorLinks.Any(l=>l.BodyIndex==body.Index && (_water.ContainsKey(l.Hash) ||
                    _sources.Values.Any(other=>other!=doc && other.ActorLinks.Any(x=>x.Hash==l.Hash))))) return null;
            owner = doc;
        }
        return owner;
    }

    internal Dictionary<string,BphscDocument> Rebuild(Dictionary<ulong,Matrix4x4> moves, Dictionary<ulong,Matrix4x4> groups,
        Dictionary<ulong,Matrix4x4> members)
    {
        var result = new Dictionary<string,BphscDocument>(StringComparer.OrdinalIgnoreCase);
        var files = new Dictionary<string,Dictionary<ulong,Matrix4x4>>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id,delta) in moves)
        {
            if (_protected.Contains(id)) throw new NotSupportedException("Ambiguous field collision ownership.");
            void Include(string file)
            {
                if (!files.TryGetValue(file,out var batch)) files[file] = batch = new();
                batch[id] = delta;
            }
            if (_owners.TryGetValue(id,out var owner) && owner.Link.FirstInstance != uint.MaxValue) Include(owner.Path);
            if (_water.TryGetValue(id,out string? path)) Include(path);
        }
        foreach (var (path,batch) in files) result.Add(path,_sources[path].TransformFieldActors(batch));
        if (groups.Count == 0) return result;
        foreach (var (path,source) in _sources)
        foreach (var body in source.Bodies)
        {
            if (!groups.TryGetValue(body.PlacementGroupId,out var delta)) continue;
            // Apply only the part of each member's world motion not supplied
            // by the body frame. This also handles a pivot moved back to its
            // starting point after the assembly has already been relocated.
            if (!Matrix4x4.Invert(delta,out var undoPivot)) throw new InvalidDataException("Singular group pivot.");
            var relative = new Dictionary<ulong,Matrix4x4>();
            foreach (var link in source.ActorLinks.Where(l=>l.BodyIndex==body.Index && l.FirstInstance!=uint.MaxValue))
            {
                var motion = members.GetValueOrDefault(link.Hash,Matrix4x4.Identity);
                if (motion != delta) relative.Add(link.Hash,motion * undoPivot);
            }
            if (relative.Count==0 && delta==Matrix4x4.Identity) continue;
            var current = result.GetValueOrDefault(path,source);
            var tile = relative.Count > 0 ? current.TransformFieldActors(relative) :
                current == source ? BphscDocument.ParseField(source.Snapshot()) : current;
            result[path] = tile;
            if (delta == Matrix4x4.Identity) continue;
            var position = Vector3.Transform(body.Position,delta);
            var rotation = ShrineTransform.SameLinear(delta,Matrix4x4.Identity) ? body.Rotation :
                ShrineTransform.FromMatrix(ShrinePlacementEditor.BodyPose(body) * delta).Rotation;
            tile.SetBody(body.Index,position,rotation);
        }
        return result;
    }
}
