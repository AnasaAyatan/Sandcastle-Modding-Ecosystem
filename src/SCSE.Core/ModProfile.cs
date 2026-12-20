using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Core;

public sealed class ModProfile
{
    public int SchemaVersion { get; set; }
    public string Id { get; set; } = "";
    public string[] Enabled { get; set; } = Array.Empty<string>();
}

/// <summary>Explicit enable-only selection; no dependency is silently enabled.</summary>
public static class ProfilePlanner
{
    private static readonly Regex Id = new(@"\A[a-z0-9][a-z0-9._-]{2,79}\z", RegexOptions.CultureInvariant);

    public static LoadPlan Plan(ModProfile profile, IEnumerable<ModManifest> inventory, string build, string api)
    {
        if (profile is null) throw new ArgumentNullException(nameof(profile));
        if (inventory is null) throw new ArgumentNullException(nameof(inventory));
        var errors = new List<string>();
        if (profile.SchemaVersion != 1 || profile.Id is null || !Id.IsMatch(profile.Id) ||
            profile.Enabled is null || profile.Enabled.Length > 1000)
            return new LoadPlan(Array.Empty<string>(), new[] { "Invalid profile schema, ID or enabled list." });
        var requested = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in profile.Enabled)
            if (id is null || !Id.IsMatch(id) || !requested.Add(id))
                errors.Add("Invalid or duplicate enabled mod ID.");
        if (errors.Count > 0) return new LoadPlan(Array.Empty<string>(), errors);

        var selected = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        foreach (var manifest in inventory)
        {
            if (manifest is null || manifest.Id is null)
            {
                errors.Add("Invalid inventory manifest.");
                continue;
            }
            if (!requested.Contains(manifest.Id)) continue;
            if (!selected.TryAdd(manifest.Id, manifest))
                errors.Add($"{manifest.Id}: ambiguous enabled mod ID.");
        }
        foreach (var id in requested.OrderBy(x => x, StringComparer.Ordinal))
            if (!selected.ContainsKey(id)) errors.Add($"{id}: requested mod not installed.");
        if (errors.Count > 0) return new LoadPlan(Array.Empty<string>(), errors);
        return DependencyPlanner.Plan(selected.Values, build, api);
    }
}
