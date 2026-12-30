using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Infrastructure;

/// <summary>Data-only configuration declarations. No expression evaluation or executable code.</summary>
public sealed record ModSettingDefinition(string Key, string Label, string Kind, string Default,
    int? Min = null, int? Max = null, IReadOnlyList<string>? Choices = null, int? MaxLength = null)
{
    public bool IsValidValue(string? value)
    {
        if (value is null || value.Length > ModSettings.MaxValueLength || value.Any(char.IsControl)) return false;
        return Kind switch
        {
            "boolean" => value is "true" or "false",
            "integer" => int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                && value == number.ToString(CultureInfo.InvariantCulture) && Min.HasValue && Max.HasValue && number >= Min.Value && number <= Max.Value,
            "choice" => Choices is not null && Choices.Contains(value, StringComparer.Ordinal),
            "text" => MaxLength.HasValue && value.Length <= MaxLength.Value,
            _ => false
        };
    }

    public string Description => Kind switch
    {
        "boolean" => "true or false",
        "integer" => $"Integer {Min} to {Max}",
        "choice" => string.Join(", ", Choices ?? Array.Empty<string>()),
        "text" => $"Text, up to {MaxLength} characters",
        _ => "Unknown type"
    };
}

public sealed record EffectiveSetting(ModSettingDefinition Definition, string Value, bool IsOverride);
public sealed record ModSettingsView(long Revision, string Profile, string Hash, string ModId, string Version,
    IReadOnlyList<EffectiveSetting> Settings)
{
    public bool RuntimeEnabled => false;
}

public static class ModSettings
{
    public const string ArchivePath = "payload/scmm.settings.json";
    internal const int MaxDeclarationBytes = 32 * 1024;
    internal const int MaxSettings = 32;
    internal const int MaxValueLength = 128;
    private static readonly Regex KeyPattern = new(@"\A[a-z][a-z0-9._-]{0,47}\z", RegexOptions.CultureInvariant);
    internal static bool ValidKey(string? key) => key is not null && KeyPattern.IsMatch(key);
    internal static bool ValidStoredValue(string? value) => value is not null && value.Length <= MaxValueLength && !value.Any(char.IsControl);

    public static IReadOnlyList<ModSettingDefinition> Read(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxDeclarationBytes) throw new InvalidDataException("Settings declaration too large.");
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
        var root = doc.RootElement;
        // Fields rejects duplicates on the root and every setting. All other fields are scalars or string lists.
        Fields(root, "schemaVersion", "settings");
        if (Int(root, "schemaVersion") != 1) throw new InvalidDataException("Unsupported settings schema.");
        var array = root.GetProperty("settings");
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > MaxSettings)
            throw new InvalidDataException("Invalid settings list.");
        var definitions = new List<ModSettingDefinition>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected setting object.");
            var kind = Str(item, "kind");
            string[] common = { "key", "label", "kind", "default" };
            string[] extra = kind switch
            {
                "boolean" => Array.Empty<string>(),
                "integer" => new[] { "min", "max" },
                "choice" => new[] { "choices" },
                "text" => new[] { "maxLength" },
                _ => throw new InvalidDataException("Unknown setting kind.")
            };
            Fields(item, common.Concat(extra).ToArray());
            string key = Str(item, "key"), label = Str(item, "label"), def = Str(item, "default");
            if (!ValidKey(key) || !keys.Add(key) || string.IsNullOrWhiteSpace(label) || label.Length > 80 || label.Any(char.IsControl))
                throw new InvalidDataException("Invalid or duplicate setting key/label.");
            int? min = null, max = null, length = null;
            IReadOnlyList<string>? choices = null;
            if (kind == "integer")
            {
                min = Int(item, "min"); max = Int(item, "max");
                if (min < -1000000 || max > 1000000 || min > max) throw new InvalidDataException("Invalid integer setting bounds.");
            }
            else if (kind == "choice")
            {
                var values = item.GetProperty("choices");
                if (values.ValueKind != JsonValueKind.Array || values.GetArrayLength() is < 1 or > 24)
                    throw new InvalidDataException("Invalid choice list.");
                var list = values.EnumerateArray().Select(StringValue).ToArray();
                if (list.Any(x => string.IsNullOrWhiteSpace(x) || x.Length > 80 || x.Any(char.IsControl)) ||
                    list.Distinct(StringComparer.Ordinal).Count() != list.Length)
                    throw new InvalidDataException("Invalid or duplicate choice.");
                choices = Array.AsReadOnly(list);
            }
            else if (kind == "text")
            {
                length = Int(item, "maxLength");
                if (length is < 1 or > MaxValueLength) throw new InvalidDataException("Invalid text limit.");
            }
            var definition = new ModSettingDefinition(key, label, kind, def, min, max, choices, length);
            if (!definition.IsValidValue(def)) throw new InvalidDataException("Invalid setting default.");
            definitions.Add(definition);
        }
        return definitions.AsReadOnly();
    }

    private static void Fields(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Expected settings object.");
        var fields = new HashSet<string>(names, StringComparer.Ordinal);
        foreach (var p in element.EnumerateObject())
            if (!fields.Remove(p.Name)) throw new InvalidDataException("Unexpected settings field.");
        if (fields.Count != 0) throw new InvalidDataException("Missing settings field.");
    }
    private static string Str(JsonElement value, string field)
    {
        if (!value.TryGetProperty(field, out var item)) throw new InvalidDataException($"Missing setting field {field}.");
        return StringValue(item);
    }
    private static string StringValue(JsonElement value) =>
        value.ValueKind == JsonValueKind.String && value.GetString() is string s ? s : throw new InvalidDataException("Expected settings string.");
    private static int Int(JsonElement value, string field) =>
        value.TryGetProperty(field, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out int number)
            ? number : throw new InvalidDataException("Expected settings integer.");
}
