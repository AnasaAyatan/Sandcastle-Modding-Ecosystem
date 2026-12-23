namespace Sandcastle.Mods.Sdk;

/// <summary>Provisional API; game capabilities will be added only after runtime verification.</summary>
public static class SdkInfo
{
    public const string ApiVersion = "0.1.0";
    public const string ProductVersion = "0.10.0";
}

public enum ModLogLevel { Information, Warning, Error }

/// <summary>Game-independent context. This does not expose Unity or proprietary types.</summary>
public interface IModContext
{
    string ModId { get; }
    string ApiVersion { get; }
    void Log(ModLogLevel level, string message);
}

/// <summary>Optional immutable configuration capability. Values have already
/// been validated by the host; unknown keys are not supplied.</summary>
public interface IModConfigurationContext : IModContext
{
    bool TryGetSetting(string key, out string? value);
}

/// <summary>
/// Draft lifecycle for trusted plugin instances. Stop must tolerate partial initialization,
/// including an exception during Initialize or Start. No live game calls are supported yet.
/// </summary>
public interface IModPlugin
{
    void Initialize(IModContext context);
    void Start();
    void Stop();
}
