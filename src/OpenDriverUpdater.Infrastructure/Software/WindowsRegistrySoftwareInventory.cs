using System.Security.Cryptography;
using System.Text;
using OpenDriverUpdater.Core.Interfaces;
using OpenDriverUpdater.Core.Models;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace OpenDriverUpdater.Infrastructure.Software;

internal sealed record RegistryProgramEntry(string Scope, string View, string Key, string? Name, string? Version, bool Hidden = false);

/// <summary>Read-only Add/Remove Programs inventory, not an update catalog. No uninstall command or icon path read.</summary>
internal static class WindowsRegistrySoftwareInventory
{
    private const int MaxEntries = 10000;

    internal static SoftwareInventorySnapshot Build(IEnumerable<RegistryProgramEntry> entries, bool partial = false)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var apps = new List<InstalledApp>();
        foreach (var entry in entries)
        {
            if (apps.Count >= MaxEntries) { partial = true; break; }
            if (entry.Hidden || string.IsNullOrWhiteSpace(entry.Name)) continue;
            var name = Clean(entry.Name);
            var version = Clean(entry.Version);
            if (string.IsNullOrWhiteSpace(name)) continue;
            // The same key can be shared between registry views; deduplicate only
            // identical records in the same scope, not similar names or publishers.
            var identity = string.Join('\0', entry.Scope, entry.Key, name, version ?? "");
            if (!seen.Add(identity)) continue;
            var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
                string.Join('\0', entry.Scope, entry.View, entry.Key))));
            apps.Add(new InstalledApp
            {
                Id = "arp:" + id,
                Name = name!,
                InstalledVersion = version,
                InventoryOnly = true,
                Source = null,
                AvailableVersion = null
            });
        }
        return new(apps, SoftwareInventoryBackend.WindowsRegistry, partial);
    }

    private static string? Clean(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        // Bound individual display fields and remove control/format characters.
        var text = new string(value.Take(2048).Where(c => !char.IsControl(c) &&
            char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format).ToArray()).Trim();
        return text.Length == 0 ? null : text;
    }

    internal static Task<SoftwareInventorySnapshot> ReadAsync(ILoggerService logger, CancellationToken cancellationToken)
    {
#if WINDOWS
        if (OperatingSystem.IsWindows())
            return Task.Run(() => Read(logger, cancellationToken), cancellationToken);
#endif
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Build([], partial: true));
    }

#if WINDOWS
    private static SoftwareInventorySnapshot Read(ILoggerService logger, CancellationToken ct)
    {
        var entries = new List<RegistryProgramEntry>();
        bool partial = false;
        var views = Environment.Is64BitOperatingSystem
            ? new[] { RegistryView.Registry64, RegistryView.Registry32 }
            : new[] { RegistryView.Registry32 };
        foreach (var hive in new[] { RegistryHive.LocalMachine, RegistryHive.CurrentUser })
        foreach (var view in views)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var root = baseKey.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", writable: false);
                if (root is null) continue;
                foreach (var key in root.GetSubKeyNames())
                {
                    ct.ThrowIfCancellationRequested();
                    if (entries.Count >= MaxEntries) return Build(entries, partial: true);
                    try
                    {
                        using var sub = root.OpenSubKey(key, writable: false);
                        if (sub is null) continue;
                        entries.Add(new(hive.ToString(), view.ToString(), key,
                            sub.GetValue("DisplayName", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                            sub.GetValue("DisplayVersion", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string,
                            sub.GetValue("SystemComponent") is int hidden && hidden == 1));
                    }
                    catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
                    { partial = true; }
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            { partial = true; }
        }
        if (partial) logger.Warn("Some Windows program inventory registry locations were unavailable.");
        return Build(entries, partial);
    }
#endif
}
