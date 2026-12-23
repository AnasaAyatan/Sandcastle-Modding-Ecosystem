using Sandcastle.Mods.Core;
using Sandcastle.Mods.Runtime;
using Sandcastle.Mods.Sdk;

namespace Sandcastle.Mods.ManagedHost;

/// <summary>Fixed original two-plugin exercise. It accepts only the bytes
/// supplied by the developer preview's embedded resource, not vault packages.</summary>
public static class EmbeddedSampleExercise
{
    public static SimulationReport Run(byte[] sample, IReadOnlyList<SceneObservation>? observations = null)
    {
        var core = ManagedPlugins.Inspect(sample, ManagedPreviewContract.CoreEntry);
        var extension = ManagedPlugins.Inspect(sample, ManagedPreviewContract.ExtensionEntry);
        if (core.Name != ManagedPreviewContract.SampleAssembly || extension.Name != core.Name)
            throw new InvalidDataException("Unexpected embedded sample assembly identity.");
        ModManifest Manifest(string id, Dependency[] dependencies) => new()
        {
            SchemaVersion = 1, Id = id, Name = id, Version = "1.0.0", ApiVersion = "=0.1.0",
            GameBuilds = new[] { ManagedPreviewContract.Build }, Dependencies = dependencies
        };
        var plan = DependencyPlanner.Plan(new[]
        {
            Manifest(ManagedPreviewContract.CoreId, Array.Empty<Dependency>()),
            Manifest(ManagedPreviewContract.ExtensionId, new[] { new Dependency { Id = ManagedPreviewContract.CoreId, Version = "*" } })
        }, ManagedPreviewContract.Build, SdkInfo.ApiVersion);
        return ManagedPlugins.Exercise(plan, new[]
        {
            new ManagedCode(ManagedPreviewContract.CoreId, ManagedPreviewContract.CoreEntry, sample,
                new Dictionary<string,string>(StringComparer.Ordinal) { ["greeting"] = ManagedPreviewContract.Greeting }),
            new ManagedCode(ManagedPreviewContract.ExtensionId, ManagedPreviewContract.ExtensionEntry, sample,
                new Dictionary<string,string>(StringComparer.Ordinal))
        }, observations);
    }
}
