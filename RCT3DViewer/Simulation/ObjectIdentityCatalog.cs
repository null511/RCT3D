using System.Collections.Frozen;
using System.Text.Json;

namespace RCT3D.Simulation;

public sealed class ObjectIdentityCatalog
{
    private readonly FrozenDictionary<(string Category, uint Hash), Identity[]> identities;

    private ObjectIdentityCatalog(FrozenDictionary<(string, uint), Identity[]> identities) => this.identities = identities;

    public static ObjectIdentityCatalog Parse(ReadOnlySpan<byte> json)
    {
        using var document = JsonDocument.Parse(json.ToArray());
        if (document.RootElement.ValueKind != JsonValueKind.Array)
            throw new InvalidDataException("OpenRCT2 object identity catalog is not an array.");

        var entries = new Dictionary<(string, uint), HashSet<Identity>>();
        foreach (var item in document.RootElement.EnumerateArray()) {
            var category = item.GetProperty("Category").GetString();
            var identifier = item.GetProperty("Identifier").GetString();
            var descriptor = item.GetProperty("Descriptor").GetString();
            var hash = item.GetProperty("Hash").GetUInt32();
            if (category is not ("accessory" or "wall" or "small_scenery" or "surface" or "railing" or "ride") || identifier is null || descriptor is null)
                throw new InvalidDataException("OpenRCT2 returned an invalid object identity record.");

            var key = (category, hash);
            if (!entries.TryGetValue(key, out var values)) {
                values = [];
                entries.Add(key, values);
            }
            values.Add(new Identity(identifier, identifier.Length == 0 ? descriptor : string.Empty));
        }

        return new ObjectIdentityCatalog(entries.ToFrozenDictionary(pair => pair.Key, pair => pair.Value.ToArray()));
    }

    public string Describe(string category, uint hash)
    {
        var hashText = $"{hash:X8}";
        if (hash == 0 || !identities.TryGetValue((category, hash), out var matches) || matches.Length == 0)
            return $"unknown object (hash {hashText})";
        if (matches.Length != 1)
            return $"ambiguous objects [{string.Join(", ", matches.Select(Format).Order(StringComparer.Ordinal))}] (hash {hashText})";
        return $"{Format(matches[0])} (hash {hashText})";
    }

    public string? GetAssetName(string category, uint hash, string objectType)
    {
        if (hash == 0 || !identities.TryGetValue((category, hash), out var matches) || matches.Length != 1)
            return null;
        var parts = matches[0].Identifier.Split('.', 3);
        if (parts.Length != 3 || parts[1] != objectType || parts[0].Length == 0 || parts[2].Length == 0)
            return null;
        var name = $"{parts[0]}.{parts[2]}";
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-') ? name : null;
    }

    private static string Format(Identity identity) => identity.Identifier.Length > 0
        ? identity.Identifier
        : identity.Descriptor.Length > 0 ? $"legacy descriptor {identity.Descriptor}" : "unavailable identifier";

    private sealed record Identity(string Identifier, string Descriptor);
}
