using System.Text.Json;
using System.Text.Json.Serialization;
using Sandcastle.Mods.Core;

namespace Sandcastle.Mods.Infrastructure;

public static class ManifestReader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 16
    };

    public static ModManifest Read(string path)
    {
        if (new FileInfo(path).Length > 64 * 1024)
            throw new InvalidDataException("Manifest exceeds 64 KiB.");
        return ReadJson(File.ReadAllText(path));
    }

    internal static ModManifest ReadJson(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > 64 * 1024)
            throw new InvalidDataException("Manifest exceeds 64 KiB.");
        using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        RejectDuplicateProperties(document.RootElement);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Manifest must be an object.");
        foreach (var required in new[] { "schemaVersion", "id", "name", "version", "apiVersion", "gameBuilds", "dependencies", "conflicts" })
            if (!document.RootElement.TryGetProperty(required, out _))
                throw new InvalidDataException($"Required manifest field missing: {required}");
        return JsonSerializer.Deserialize<ModManifest>(json, Options)
            ?? throw new InvalidDataException("Manifest must be an object.");
    }

    internal static void RejectDuplicateProperties(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in value.EnumerateObject())
            {
                if (!names.Add(property.Name))
                    throw new InvalidDataException($"Duplicate JSON property: {property.Name}");
                RejectDuplicateProperties(property.Value);
            }
        }
        else if (value.ValueKind == JsonValueKind.Array)
            foreach (var child in value.EnumerateArray()) RejectDuplicateProperties(child);
    }
}
