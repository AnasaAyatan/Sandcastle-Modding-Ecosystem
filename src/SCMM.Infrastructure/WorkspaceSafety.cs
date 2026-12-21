namespace Sandcastle.Mods.Infrastructure;

internal static class WorkspaceSafety
{
    // Known observed Windows Unity save-tree naming. This is a conservative
    // path guard, not discovery of all possible save locations.
    internal static bool IsKnownSaveDirectory(DirectoryInfo directory) =>
        string.Equals(directory.Name, "Sandcastle", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(directory.Parent?.Name, "BubblebirdStudio", StringComparison.OrdinalIgnoreCase);
}
