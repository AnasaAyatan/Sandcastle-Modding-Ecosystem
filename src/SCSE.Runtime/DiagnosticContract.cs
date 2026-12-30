using System.Security.Cryptography;

namespace Sandcastle.Mods.Runtime;

/// <summary>Stable diagnostic evidence format, not a grant of runtime capability.</summary>
public static class DiagnosticContract
{
    public const int SchemaVersion = 2;
    public const string EventName = "scse.diagnostic.preflight.v2";
    // Reviewed archive identity, not a compatibility or publisher-signature claim.
    public static bool MatchesLoader(string core, string il2cpp) =>
        core == "8C3FF9591881426EB4A271CDD1969EEC5B7E3F29F164EE070FBDDAED18A465AF" &&
        il2cpp == "E46B8D51D34F09317897AD0797302055E193C5FDAD7DD2CAC8710C41C28A76B7";
    public const int ObservedLoaderBuild = 794;
    public const string ObservedLoaderArchive = "BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794+54792c7.zip";
    public const string ObservedLoaderUrl = "https://builds.bepinex.dev/projects/bepinex_be/794/BepInEx-Unity.IL2CPP-win-x64-6.0.0-be.794%2B54792c7.zip";
    public const long ObservedLoaderBytes = 40460870;
    public const string ObservedLoaderSha256 = "0DB23E255F957D8C8E1EB5FA4C3A02487B14B9440EB2864ABF30E9EC76CA1F60";
    public const string RetiredLoader793Sha256 = "5B63D7D0E92A2448CCD13B738FF95FF1CC1026C6D718555D4DF8E6C824953AC4";

    // A retired archive can only be inspected for recovery of a previously recorded trial.
    public static bool IsTrialLoader(string digest, bool recoveryOnly = false) =>
        digest == ObservedLoaderSha256 || (recoveryOnly && digest == RetiredLoader793Sha256);
    public static IReadOnlyList<string> AssemblyNames { get; } = Array.AsReadOnly(new[]
    {
        "SCSE.BepInEx.dll", "SCSE.Runtime.dll", "SCSE.Sdk.dll", "BepInEx.Core.dll", "BepInEx.Unity.IL2CPP.dll"
    });

    /// <summary>Hash a loaded assembly's on-disk file with APIs supported by the .NET 6 host.</summary>
    public static string FingerprintAssemblyFile(string path)
    {
        if (string.IsNullOrEmpty(path)) throw new InvalidDataException("Assembly location unavailable.");
        var flags = File.GetAttributes(path);
        if ((flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new InvalidDataException("Expected a regular assembly file.");
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long length = file.Length;
        if (length <= 0 || length > 128L * 1024 * 1024) throw new InvalidDataException("Assembly size invalid.");
        using var sha = SHA256.Create();
        string digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
        if (file.Length != length || file.Position != length)
            throw new InvalidDataException("Assembly changed during fingerprinting.");
        return digest;
    }
}
