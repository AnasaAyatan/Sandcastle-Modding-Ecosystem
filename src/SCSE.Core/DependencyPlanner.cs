using System.Text.RegularExpressions;

namespace Sandcastle.Mods.Core;

public static class DependencyPlanner
{
    private static readonly Regex IdPattern = new(
        @"\A[a-z0-9][a-z0-9._-]{2,79}\z", RegexOptions.CultureInvariant);
    private static readonly Regex BuildPattern = new(
        @"\A[1-9][0-9]{0,19}\z", RegexOptions.CultureInvariant);

    private static bool ValidId(string? value) =>
        value is not null && IdPattern.IsMatch(value);
    private static bool ValidBuild(string? value) =>
        value is not null && BuildPattern.IsMatch(value);

    public static LoadPlan Plan(IEnumerable<ModManifest> manifests, string gameBuild, string apiVersion)
    {
        var errors = new List<string>();
        var selected = new Dictionary<string, ModManifest>(StringComparer.Ordinal);
        if (!ValidBuild(gameBuild)) errors.Add("Invalid target Steam build ID.");
        if (!StableVersions.TryVersion(apiVersion, out var api))
            errors.Add("Invalid target API version.");

        foreach (var m in manifests)
        {
            if (m is null) { errors.Add("Null manifest."); continue; }
            if (!ValidId(m.Id)) { errors.Add("Invalid mod ID."); continue; }
            if (!selected.TryAdd(m.Id, m)) { errors.Add($"Duplicate mod ID: {m.Id}"); continue; }
            if (m.SchemaVersion != 1) errors.Add($"{m.Id}: unsupported manifest schema.");
            if (string.IsNullOrWhiteSpace(m.Name) || m.Name.Length > 120)
                errors.Add($"{m.Id}: invalid name.");
            if (!StableVersions.TryVersion(m.Version, out _))
                errors.Add($"{m.Id}: invalid stable version.");
            if (!StableVersions.TrySatisfies(m.ApiVersion, api, out var apiOk))
                errors.Add($"{m.Id}: invalid API range.");
            else if (!apiOk) errors.Add($"{m.Id}: incompatible SCSE API.");
            if (m.GameBuilds is null || m.GameBuilds.Length == 0 ||
                m.GameBuilds.Any(x => !ValidBuild(x)) ||
                !m.GameBuilds.Contains(gameBuild, StringComparer.Ordinal))
                errors.Add($"{m.Id}: game build is not explicitly supported.");
            if (m.Dependencies is null || m.Conflicts is null)
            {
                errors.Add($"{m.Id}: dependencies/conflicts must be arrays.");
                continue;
            }
            var depIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in m.Dependencies)
            {
                if (d is null || !ValidId(d.Id)) { errors.Add($"{m.Id}: invalid dependency ID."); continue; }
                if (d.Id == m.Id || !depIds.Add(d.Id))
                    errors.Add($"{m.Id}: self or duplicate dependency {d.Id}.");
                if (!StableVersions.TrySatisfies(d.Version, api, out _))
                    errors.Add($"{m.Id}: malformed dependency range for {d.Id}.");
            }
            var conflictIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var c in m.Conflicts)
            {
                if (!ValidId(c) || c == m.Id || !conflictIds.Add(c))
                    errors.Add($"{m.Id}: invalid, self or duplicate conflict.");
            }
        }
        if (errors.Count > 0) return new LoadPlan(Array.Empty<string>(), errors);

        var incoming = selected.Keys.ToDictionary(k => k, _ => 0, StringComparer.Ordinal);
        var outgoing = selected.Keys.ToDictionary(k => k, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var m in selected.Values.OrderBy(m => m.Id, StringComparer.Ordinal))
        {
            foreach (var d in m.Dependencies)
            {
                if (!selected.TryGetValue(d.Id, out var dependency))
                {
                    errors.Add($"{m.Id}: missing dependency {d.Id}.");
                    continue;
                }
                if (!StableVersions.TryVersion(dependency.Version, out var v) ||
                    !StableVersions.TrySatisfies(d.Version, v, out var ok) || !ok)
                    errors.Add($"{m.Id}: incompatible dependency version for {d.Id}.");
                outgoing[d.Id].Add(m.Id);
                incoming[m.Id]++;
            }
            foreach (var c in m.Conflicts)
                if (selected.ContainsKey(c)) errors.Add($"{m.Id}: conflicts with {c}.");
        }
        if (errors.Count > 0) return new LoadPlan(Array.Empty<string>(), errors);

        var ready = new SortedSet<string>(incoming.Where(kv => kv.Value == 0).Select(kv => kv.Key),
            StringComparer.Ordinal);
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var id = ready.First();
            ready.Remove(id);
            order.Add(id);
            foreach (var dependent in outgoing[id])
                if (--incoming[dependent] == 0) ready.Add(dependent);
        }
        if (order.Count != selected.Count)
            return new LoadPlan(Array.Empty<string>(), new[] { "Dependency cycle detected; no load plan permitted." });
        return new LoadPlan(order, Array.Empty<string>());
    }
}
