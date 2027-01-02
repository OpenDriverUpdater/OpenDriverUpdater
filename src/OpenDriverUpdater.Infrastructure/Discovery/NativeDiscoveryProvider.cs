using System.ComponentModel;
using System.Text;
using System.Text.Json;
using OpenDriverUpdater.Core.Discovery;
using OpenDriverUpdater.Infrastructure.Install;

namespace OpenDriverUpdater.Infrastructure.Discovery;

/// <summary>Explicit OS-native, read-only discovery. No fallback to a different platform or installer.</summary>
public static class NativeDiscoveryProvider
{
    public static IReadOnlyList<IUpdateDiscoveryProvider> Create(bool includeFirmware = false)
    {
        var environment = new Dictionary<string, string> { ["LC_ALL"] = "C", ["LANG"] = "C" };
        return Create(NativeDiscoveryPlatform.Current(), File.Exists,
            new SystemProcessRunner(new UTF8Encoding(false), environment, maxOutputChars: 65536, closeInput: true),
            includeFirmware,
            new SystemProcessRunner(new UTF8Encoding(false), environment, maxOutputChars: 65536, closeInput: true,
                unsetEnvironment: PackageKitDiscovery.ProxyVariables), PackageKitDiscovery.IsSystemTool);
    }

    internal static IReadOnlyList<IUpdateDiscoveryProvider> Create(NativeDiscoveryPlatform platform,
        Func<string, bool> exists, IProcessRunner runner, bool includeFirmware = false, IProcessRunner? packageKitRunner = null,
        Func<string, bool>? packageKitExists = null)
    {
        const string offline = "Uses existing local update metadata; results may be stale or incomplete.";
        const string linux = "Uses existing configured distribution package metadata (which can include third-party repositories); not a driver-matching result.";
        string? Find(params string[] paths) => paths.FirstOrDefault(exists);
        var providers = new List<IUpdateDiscoveryProvider>();
        void Add(string name, UpdateDiscoveryKind kind, string? path, string[] args, string note,
            int[]? extraSuccess = null, bool firmwareJson = false) =>
            providers.Add(new CommandDiscovery(name, kind, path, args, note, runner, extraSuccess ?? [], firmwareJson));

        switch (platform.OS)
        {
            case DiscoveryOs.Windows:
                // WUA uses the built-in service and its existing corporate/Windows Update policy.
                // A single bounded PowerShell process queries the cached driver classification.
                var powershell = Path.Combine(platform.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
                Add("Windows Update Agent (cached driver search)", UpdateDiscoveryKind.Driver,
                    Path.IsPathFullyQualified(powershell) && exists(powershell) ? powershell : null,
                    ["-NoLogo", "-NoProfile", "-NonInteractive", "-Command", WindowsDriverSearch],
                    offline + " WUA driver entries may include firmware-class packages; this report is not installation approval.");
                break;
            case DiscoveryOs.MacOS:
                Add("Apple Software Update", UpdateDiscoveryKind.AppleSystem, Find("/usr/sbin/softwareupdate"),
                    ["--list"], "Apple-compatible system/software updates; may use the network for metadata. Firmware may be bundled with macOS. No separate driver matching. App Store and third-party managed software updates are outside this report.");
                break;
            case DiscoveryOs.Linux:
                switch (platform.Family)
                {
                    case LinuxFamily.Debian:
                        Add("APT cached upgrade simulation", UpdateDiscoveryKind.SystemPackage, Find("/usr/bin/apt-get", "/bin/apt-get"),
                            ["--simulate", "--no-download", "upgrade"], linux + " Simulation only; no package changes.");
                        break;
                    case LinuxFamily.Fedora:
                        var dnf5 = Find("/usr/bin/dnf5", "/bin/dnf5");
                        if (dnf5 is not null)
                            Add("DNF5 cached package updates", UpdateDiscoveryKind.SystemPackage, dnf5,
                                ["--cacheonly", "check-upgrade"], linux, [100]);
                        else
                            Add("DNF cached package updates", UpdateDiscoveryKind.SystemPackage, Find("/usr/bin/dnf", "/bin/dnf"),
                                ["--cacheonly", "check-update"], linux, [100]);
                        break;
                    case LinuxFamily.Suse:
                        Add("Zypper cached package updates", UpdateDiscoveryKind.SystemPackage, Find("/usr/bin/zypper", "/bin/zypper"),
                            ["--non-interactive", "--no-refresh", "list-updates"], linux);
                        break;
                    case LinuxFamily.Arch:
                        Add("Pacman cached package updates", UpdateDiscoveryKind.SystemPackage, Find("/usr/bin/pacman", "/bin/pacman"),
                            ["-Qu"], linux);
                        break;
                    case LinuxFamily.Alpine:
                        Add("APK cached package updates", UpdateDiscoveryKind.SystemPackage, Find("/sbin/apk", "/usr/sbin/apk", "/usr/bin/apk"),
                            ["--no-network", "version", "-l", "<"], linux);
                        break;
                    default:
                        Add("Linux package provider", UpdateDiscoveryKind.SystemPackage, null, [],
                            "Unknown or unsupported distribution family. No package manager was guessed from PATH.");
                        break;
                }
                // Keep one primary system-package report. PackageKit is optional and
                // detects the backend role at query time; --providers never launches it.
                var pkcon = new[] { "/usr/bin/pkcon", "/bin/pkcon" }
                    .FirstOrDefault(packageKitExists ?? exists);
                if (pkcon is not null)
                    providers[providers.Count - 1] = new PackageKitDiscovery(pkcon,
                        providers[providers.Count - 1], packageKitRunner ?? runner);
                if (includeFirmware)
                    Add("fwupd configured firmware metadata", UpdateDiscoveryKind.Firmware, Find("/usr/bin/fwupdmgr", "/bin/fwupdmgr"),
                        ["--json", "--no-metadata-check", "--no-unreported-check", "--no-reboot-check", "--no-remote-check", "get-updates"],
                        "Only already available configured fwupd metadata (often LVFS); no refresh, downloads, installation, or reboot.", [2], true);
                break;
            default:
                Add("Native update provider", UpdateDiscoveryKind.SystemPackage, null, [], "This operating system is not supported by discovery.");
                break;
        }
        return providers;
    }

    // No user-controlled arguments, no installation/download/acceptance API, no online scan.
    internal const string WindowsDriverSearch = """
        $ErrorActionPreference = 'Stop'
        [Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
        $session = New-Object -ComObject Microsoft.Update.Session
        $searcher = $session.CreateUpdateSearcher()
        $searcher.Online = $false
        $searcher.CanAutomaticallyUpgradeService = $false
        $result = $searcher.Search("IsInstalled=0 and IsHidden=0 and Type='Driver'")
        if ([int]$result.ResultCode -ne 2) { Write-Error 'Windows Update search was incomplete'; exit 1 }
        Write-Output ('Driver updates in cached search: ' + $result.Updates.Count)
        foreach ($entry in $result.Updates) { Write-Output $entry.Title }
        """;

    internal static string SafeText(string text) =>
        new(text.Replace("\r\n", "\n").Replace('\r', '\n').Where(c => c is '\n' or '\t' || (!char.IsControl(c) && char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format)).ToArray());

    private sealed class CommandDiscovery(string name, UpdateDiscoveryKind kind, string? path,
        string[] args, string note, IProcessRunner runner, int[] extraSuccess, bool firmwareJson) : IUpdateDiscoveryProvider
    {
        public string Name => name;
        public UpdateDiscoveryKind Kind => kind;
        public bool IsAvailable => path is not null;

        public async Task<UpdateDiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path is null)
                return new(name, kind, UpdateDiscoveryStatus.Unavailable, "", note + " Native tool unavailable.");
            try
            {
                var result = await runner.RunAsync(path, args, TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
                if (result.ExitCode != 0 && !extraSuccess.Contains(result.ExitCode))
                    return new(name, kind, UpdateDiscoveryStatus.Failed, "", note + " Native query failed; no update conclusion.", result.ExitCode);
                if (result.OutputTruncated)
                    return new(name, kind, UpdateDiscoveryStatus.Partial, "", note + " Native output exceeded the size limit; no update conclusion.", result.ExitCode);
                // An accepted exit code is not sufficient when the tool reports
                // diagnostics. Do not present partial data or raw diagnostic
                // details (which may contain local identifiers) as update results.
                if (!string.IsNullOrWhiteSpace(result.StdErr))
                    return new(name, kind, UpdateDiscoveryStatus.Partial, "", note + " Native query emitted diagnostics; no update conclusion.", result.ExitCode);
                string output;
                if (firmwareJson)
                {
                    // Do not display raw fwupd device identifiers/serials or arbitrary metadata.
                    if (result.ExitCode == 2 && string.IsNullOrWhiteSpace(result.StdOut))
                        output = "Native tool reported no action.";
                    else if (!TryFirmwareSummary(result.StdOut, out output))
                        return new(name, kind, UpdateDiscoveryStatus.Partial, "", note + " Firmware output was not recognized; no update conclusion.", result.ExitCode);
                }
                else
                    output = SafeText(result.StdOut);
                if (string.IsNullOrWhiteSpace(output)) output = "No native output; this is not proof the system is current.";
                return new(name, kind, UpdateDiscoveryStatus.Completed, output.Trim(), note, result.ExitCode);
            }
            catch (OperationCanceledException) { throw; }
            catch (TimeoutException)
            {
                return new(name, kind, UpdateDiscoveryStatus.Failed, "", note + " Native query timed out.");
            }
            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or InvalidOperationException)
            {
                return new(name, kind, UpdateDiscoveryStatus.Failed, "", note + " Native query could not run.");
            }
        }

        private static bool TryFirmwareSummary(string json, out string output)
        {
            output = "";
            try
            {
                using var document = JsonDocument.Parse(json);
                if (!document.RootElement.TryGetProperty("Devices", out var devices) || devices.ValueKind != JsonValueKind.Array)
                    return false;
                var lines = new List<string>();
                foreach (var device in devices.EnumerateArray())
                {
                    if (!device.TryGetProperty("Name", out var name) || name.ValueKind != JsonValueKind.String ||
                        !device.TryGetProperty("Releases", out var releases) || releases.ValueKind != JsonValueKind.Array)
                        return false;
                    foreach (var release in releases.EnumerateArray())
                    {
                        if (!release.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.String)
                            return false;
                        lines.Add(SafeText($"{name.GetString()} — {version.GetString()}"));
                    }
                }
                output = lines.Count == 0 ? "No firmware releases reported by the native query." : string.Join("\n", lines);
                return true;
            }
            catch (JsonException) { return false; }
            catch (InvalidOperationException) { return false; }
        }
    }
}
