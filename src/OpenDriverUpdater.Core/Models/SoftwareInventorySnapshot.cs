namespace OpenDriverUpdater.Core.Models;

public enum SoftwareInventoryBackend { Winget, WindowsRegistry }

/// <summary>A list and its capability belong to the same query, even when the list is empty.</summary>
public sealed record SoftwareInventorySnapshot(IReadOnlyList<InstalledApp> Apps,
    SoftwareInventoryBackend Backend, bool IsPartial = false)
{
    public bool IsInventoryOnly => Backend == SoftwareInventoryBackend.WindowsRegistry;

    public string InventoryOnlyMessage =>
        $"Windows registry inventory: {Apps.Count} listed program{(Apps.Count == 1 ? "" : "s")}. " +
        (IsPartial ? "Inventory may be incomplete. " : "") +
        "WinGet is unavailable. Update availability is unknown; no updates can be installed from this inventory. " +
        "Portable and Store apps may not be listed. Restore App Installer or use the publisher's official updater.";
}
