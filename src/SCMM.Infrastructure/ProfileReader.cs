using System.Text.Json;
using Sandcastle.Mods.Core;

namespace Sandcastle.Mods.Infrastructure;

public static class ProfileReader
{
    public static ModProfile Read(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024) throw new InvalidDataException("Profile exceeds 64 KiB.");
        using var document = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { MaxDepth = 8 });
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Profile must be an object.");
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in root.EnumerateObject())
            if (!fields.Add(property.Name) || property.Name is not ("schemaVersion" or "id" or "enabled"))
                throw new InvalidDataException("Duplicate or unknown profile property.");
        if (fields.Count != 3) throw new InvalidDataException("Missing required profile field.");
        var schema = root.GetProperty("schemaVersion");
        var id = root.GetProperty("id");
        var enabled = root.GetProperty("enabled");
        if (schema.ValueKind != JsonValueKind.Number || !schema.TryGetInt32(out var version) ||
            id.ValueKind != JsonValueKind.String || enabled.ValueKind != JsonValueKind.Array ||
            enabled.GetArrayLength() > 1000)
            throw new InvalidDataException("Invalid profile field type or size.");
        var list = new List<string>();
        foreach (var item in enabled.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new InvalidDataException("Enabled mod IDs must be strings.");
            list.Add(item.GetString()!);
        }
        return new ModProfile { SchemaVersion = version, Id = id.GetString()!, Enabled = list.ToArray() };
    }
}
