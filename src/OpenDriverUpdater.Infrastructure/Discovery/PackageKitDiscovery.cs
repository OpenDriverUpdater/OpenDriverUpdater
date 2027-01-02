using System.ComponentModel;
using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Install;

namespace OpenDriverUpdater.Infrastructure.Discovery;

/// <summary>Optional common Linux package discovery; native-family fallback only for established unavailability.</summary>
internal sealed class PackageKitDiscovery(string path, IUpdateDiscoveryProvider fallback, IProcessRunner runner)
    : IUpdateDiscoveryProvider
{
    // pkcon sets daemon proxy options from the lowercase http_proxy/ftp_proxy
    // environment, even for get-roles. Do not ask it to change those settings.
    internal static readonly string[] ProxyVariables =
        ["http_proxy", "https_proxy", "ftp_proxy", "all_proxy", "no_proxy", "pac"];

    private const string Provider = "PackageKit";
    private const string Context = "PackageKit uses the installed distribution backend and configured repositories. " +
        "Existing cached metadata is preferred; the backend may contact repositories for metadata. " +
        "No explicit refresh, payload download, or installation is requested. Not a driver-matching result.";

    // Enum names from PackageKit's PkRoleEnum, printed one per line by pkcon get-roles.
    // A wholly unknown/malformed response is not evidence of a missing role.
    private static readonly HashSet<string> KnownRoles = new(StringComparer.Ordinal)
    {
        "cancel", "depends-on", "get-details", "get-files", "get-packages", "get-repo-list",
        "required-by", "get-update-detail", "get-updates", "install-files", "install-packages",
        "install-signature", "refresh-cache", "remove-packages", "repo-enable", "repo-set-data",
        "resolve", "search-details", "search-file", "search-group", "search-name", "update-packages",
        "what-provides", "accept-eula", "download-packages", "get-distro-upgrades", "get-categories",
        "get-old-transactions", "repair-system", "get-details-local", "get-files-local",
        "repo-remove", "upgrade-system"
    };

    public string Name => $"{Provider} (role checked on query; fallback: {fallback.Name})";
    public UpdateDiscoveryKind Kind => UpdateDiscoveryKind.SystemPackage;
    public bool IsAvailable => true; // Candidate executable exists; daemon/backend readiness is unverified.

    // Standard distro locations only, never PATH or a user supplied directory.
    // Reject writable-to-other binaries/directories and redirected binaries outside those locations.
    // This is not a cryptographic package signature check.
    internal static bool IsSystemTool(string candidate)
    {
        if (!OperatingSystem.IsLinux() || candidate is not ("/usr/bin/pkcon" or "/bin/pkcon") || !File.Exists(candidate)) return false;
        try
        {
            var file = new FileInfo(candidate);
            var resolved = file.ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? file.FullName;
            if (Path.GetDirectoryName(resolved) is not ("/usr/bin" or "/bin")) return false;
            const UnixFileMode writable = UnixFileMode.GroupWrite | UnixFileMode.OtherWrite;
            const UnixFileMode executable = UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute;
            var mode = File.GetUnixFileMode(resolved);
            if ((mode & writable) != 0 || (mode & executable) == 0) return false;
            foreach (var directory in new[] { "/", "/usr", "/usr/bin", Path.GetDirectoryName(candidate)! }.Distinct())
                if (Directory.Exists(directory) && (File.GetUnixFileMode(directory) & writable) != 0) return false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        { return false; }
    }

    public async Task<UpdateDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ProcessRunResult roles;
        try
        {
            roles = await runner.RunAsync(path, ["--plain", "get-roles"],
                TimeSpan.FromSeconds(15), cancellationToken).ConfigureAwait(false);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 2)
        {
            return await FallbackAsync("PackageKit executable disappeared before the role probe.", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (FileNotFoundException)
        {
            return await FallbackAsync("PackageKit executable disappeared before the role probe.", cancellationToken)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException) { return Failure("Role probe timed out; no fallback on an opaque failure."); }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        { return Failure("Role probe could not run; no fallback on an opaque failure."); }

        if (roles.OutputTruncated)
            return Partial("Role output exceeded the size limit.", roles.ExitCode);
        if (roles.ExitCode != 0)
        {
            // Only an explicit daemon-not-installed D-Bus error demonstrates
            // unavailability; arbitrary setup errors (proxy/access/timeouts) do not.
            if (roles.ExitCode == 6 && IsMissingService(roles.StdOut + "\n" + roles.StdErr))
                return await FallbackAsync("PackageKit D-Bus service is unavailable.", cancellationToken)
                    .ConfigureAwait(false);
            return Failure("Role probe failed; no fallback on an opaque failure.", roles.ExitCode);
        }
        if (!string.IsNullOrWhiteSpace(roles.StdErr) || !TryRoles(roles.StdOut, out var supportsUpdates))
            return Partial("Role output was not recognized; no fallback on an ambiguous response.", roles.ExitCode);
        if (!supportsUpdates)
            return await FallbackAsync("PackageKit backend does not advertise the get-updates role.", cancellationToken)
                .ConfigureAwait(false);

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            // Do NOT pass --noninteractive: PkTask can auto-accept signature,
            // EULA or media questions then. Closed stdin leaves default-deny
            // questions unanswered. No refresh or package operation arguments.
            var result = await runner.RunAsync(path, ["--plain", "--background", "--cache-age=-1", "get-updates"],
                TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            if (result.OutputTruncated)
                return Partial("Native output exceeded the size limit.", result.ExitCode);
            var diagnostics = !string.IsNullOrWhiteSpace(result.StdErr) || HasError(result.StdOut);
            var lines = result.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var markerIndex = Array.IndexOf(lines, "Results:");
            // Upstream pkcon also uses exit 5 for missing repositories. Accept
            // only its exact successful empty-update marker with no diagnostics.
            var noUpdates = result.ExitCode == 5 && !diagnostics &&
                markerIndex >= 0 && lines.Length == markerIndex + 2 &&
                lines[markerIndex + 1] == "There are no updates available at this time.";
            if (result.ExitCode != 0 && !noUpdates)
                return Failure("Native update query did not complete; no fallback or update conclusion.", result.ExitCode);
            if (diagnostics)
                return Partial("Native update query reported diagnostics; no update conclusion.", result.ExitCode);
            if (markerIndex < 0 || markerIndex == lines.Length - 1)
                return Partial("Native result marker was not recognized.", result.ExitCode);
            var output = noUpdates
                ? "No updates reported by PackageKit's available metadata; this is not proof the system is current."
                : NativeDiscoveryProvider.SafeText(result.StdOut).Trim();
            return new(Provider, Kind, UpdateDiscoveryStatus.Completed, output,
                Context + " A completed report does not establish that the system is current.", result.ExitCode);
        }
        catch (OperationCanceledException) { throw; }
        catch (TimeoutException) { return Failure("Native update query timed out; no fallback."); }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
        { return Failure("Native update query could not run; no fallback."); }
    }

    private static bool TryRoles(string output, out bool supportsUpdates)
    {
        supportsUpdates = false;
        var roles = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (roles.Length == 0 || roles.Any(role => role.Length > 64 ||
            role.Any(c => !(c is >= 'a' and <= 'z' or '-'))) || !roles.Any(KnownRoles.Contains))
            return false;
        supportsUpdates = roles.Contains("get-updates", StringComparer.Ordinal);
        // If the response has unknown tokens, it is safe to query an explicitly
        // advertised exact get-updates role but unsafe to infer its absence.
        return supportsUpdates || roles.All(KnownRoles.Contains);
    }

    private static bool IsMissingService(string output) =>
        output.Contains("Failed to contact PackageKit:", StringComparison.Ordinal) &&
        (output.Contains("org.freedesktop.DBus.Error.ServiceUnknown", StringComparison.Ordinal) ||
         output.Contains("org.freedesktop.DBus.Error.NameHasNoOwner", StringComparison.Ordinal));

    private static bool HasError(string output) => output.Split('\n').Any(line =>
        line.TrimStart().StartsWith("The transaction failed", StringComparison.OrdinalIgnoreCase) ||
        line.TrimStart().StartsWith("Fatal error", StringComparison.OrdinalIgnoreCase) ||
        line.TrimStart().StartsWith("Failed to contact PackageKit", StringComparison.OrdinalIgnoreCase) ||
        line.TrimStart().StartsWith("Failed to parse command line", StringComparison.OrdinalIgnoreCase) ||
        line.Contains("[N/y]", StringComparison.Ordinal) ||
        line.Contains("was not accepted", StringComparison.OrdinalIgnoreCase));

    private async Task<UpdateDiscoveryResult> FallbackAsync(string reason, CancellationToken ct)
    {
        var result = await fallback.DiscoverAsync(ct).ConfigureAwait(false);
        return result with { Note = $"{reason} Native family fallback: {result.Note}" };
    }

    private UpdateDiscoveryResult Failure(string reason, int? code = null) =>
        new(Provider, Kind, UpdateDiscoveryStatus.Failed, "", Context + " " + reason, code);
    private UpdateDiscoveryResult Partial(string reason, int? code) =>
        new(Provider, Kind, UpdateDiscoveryStatus.Partial, "", Context + " " + reason + " No update conclusion.", code);
}
