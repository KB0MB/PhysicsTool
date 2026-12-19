namespace HKCLTool;

// BotW cloth binds to local skeleton names. Support graphs instead qualify
// external player bones with Link: and leave armor-owned bones local.
internal static class BotwSkeletonNames
{
    private const string Player = "Link:";
    private const string Raul = "Link_RaulSkin:";

    internal static string Local(string name) =>
        name.StartsWith(Raul, StringComparison.OrdinalIgnoreCase) ? name[Raul.Length..] :
        name.StartsWith(Player, StringComparison.OrdinalIgnoreCase) ? name[Player.Length..] : name;

    internal static string Support(string name) =>
        name.StartsWith(Raul, StringComparison.OrdinalIgnoreCase) ? Player + name[Raul.Length..] : name;

    internal static void CheckAliases(IEnumerable<string> names, Func<string, string> map)
    {
        var originals = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in names)
        {
            var target = map(name);
            if (!originals.TryAdd(target, name) && originals[target] != name &&
                (name.StartsWith(Raul, StringComparison.OrdinalIgnoreCase) ||
                 originals[target].StartsWith(Raul, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException($"Cannot bind both '{originals[target]}' and '{name}' to BotW bone '{target}'.");
        }
    }
}
