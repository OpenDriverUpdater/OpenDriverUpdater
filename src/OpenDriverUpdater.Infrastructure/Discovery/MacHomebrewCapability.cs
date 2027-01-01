namespace OpenDriverUpdater.Infrastructure.Discovery;

/// <summary>
/// macOS Homebrew presence-only capability. Not an update-discovery provider:
/// even brew outdated can bootstrap Homebrew's Ruby/dependencies. No brew command,
/// executable validation, package metadata read, or elevation is performed.
/// </summary>
public static class MacHomebrewCapability
{
    public static string? Describe() => OperatingSystem.IsMacOS()
        ? Describe(DiscoveryOs.MacOS, File.Exists)
        : null;

    internal static string? Describe(DiscoveryOs os, Func<string, bool> exists)
    {
        if (os != DiscoveryOs.MacOS) return null;

        // Apple Silicon and Intel/Rosetta prefixes may coexist. A path
        // candidate is neither verified ownership nor proof of unique installs.
        // Do not inspect PATH, user settings, taps, or the executable itself.
        string[] standardPaths = ["/opt/homebrew/bin/brew", "/usr/local/bin/brew"];
        var candidates = standardPaths.Where(exists).ToArray();
        var presence = candidates.Length == 0
            ? "not detected at standard paths (custom prefixes not checked)"
            : $"standard-path candidate(s): {string.Join(", ", candidates)} (installation integrity not verified)";
        return $"Homebrew [managed software; presence only] — {presence}. " +
            "Automatic update query is not supported: brew can install its own runtime dependencies. " +
            "No brew command was run; no package update status is known.";
    }
}
